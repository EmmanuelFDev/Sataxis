using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class SecurityMatrixService : ISecurityMatrixService
{
    private readonly SataxisDbContext _db;
    private readonly IResourcePermissionEvaluator? _permissions;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly IAuditWriter _audit;
    private readonly IMatrixPublicBoundaryService _boundary;
    private readonly IAccessChangeTaskApplicationService? _tasks;

    public SecurityMatrixService(
        SataxisDbContext db,
        ICurrentSysUserService currentSysUser,
        IAuditWriter audit,
        IMatrixPublicBoundaryService boundary,
        IAccessChangeTaskApplicationService? tasks = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _permissions = permissions;
        _currentSysUser = currentSysUser;
        _audit = audit;
        _boundary = boundary;
        _tasks = tasks;
    }

    public Task<UseCaseResponse> DeleteMatrixAsync(Guid matrixId, CancellationToken cancellationToken = default,
        string? operationReason = null)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? DeleteLocalSecurityMatrixAsync(matrixId, operationReason, key, cancellationToken)
            : SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            return await DeleteMatrixCoreAsync(matrixId, ct, operationReason);
        }, cancellationToken, IsolationLevel.Serializable);

    private async Task<UseCaseResponse> DeleteMatrixCoreAsync(
        Guid matrixId,
        CancellationToken cancellationToken,
        string? operationReason
    )
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new ModelChangePolicyScope(nameof(SecurityMatrix), ExecutionOperationTypes.Delete)], false, cancellationToken);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var tasks = RequireTaskService();
        var mode = await tasks.ResolveActionExecutionModeAsync(
            ModelActionExecutionPolicies.SecurityMatrixEntityType,
            ExecutionOperationTypes.Delete,
            cancellationToken);
        return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyDeleteMatrixAsync(matrixId, null, null, cancellationToken, reason)
            : await PrepareGovernedMatrixDeleteAsync(matrixId, cancellationToken, reason, requirements);
    }

    public Task<UseCaseResponse> ApplyDeleteMatrixByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteMatrixAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    public Task<UseCaseResponse> ApplyPublishVersionByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyPublishVersionAsync(internalId, executionQueueItemId, cancellationToken);
    }

    public async Task<UseCaseResponse?> ValidateMatrixMutationAsync(
        Guid matrixId,
        CancellationToken cancellationToken = default
    )
    {
        var matrix = await _db.SecurityMatrices.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.PublicId == matrixId && !x.IsDeleted, cancellationToken);
        if (matrix is null)
        {
            return null;
        }

        if (matrix.CreationPending || await HasLocalProposalAsync(matrix.Id, cancellationToken))
            return UseCaseResponse.Conflict("La Matriz de Seguridad todavía tiene una propuesta sin aplicar.");
        var taskId = await PendingMatrixDeletionTaskIdAsync(matrix.Id, cancellationToken);
        if (taskId.HasValue)
        {
            return new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "entity-delete-pending",
                entity = ModelActionExecutionPolicies.SecurityMatrixEntityType,
                deletionTaskId = taskId,
                message = "La Matriz de Seguridad tiene una eliminación pendiente y no puede modificarse."
            });
        }

        var publicationTask = await PendingMatrixPublicationTaskAsync(matrix.Id, cancellationToken);
        if (publicationTask is not null)
        {
            return new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "security-matrix-publication-pending",
                entity = ModelActionExecutionPolicies.SecurityMatrixEntityType,
                publicationTaskId = publicationTask.PublicId,
                message = "La Matriz de Seguridad tiene una publicación en curso y no puede modificarse."
            });
        }

        if (await GovernedCatalogCommand.PendingAsync(_db, nameof(SecurityMatrix), matrix.Id, cancellationToken))
            return UseCaseResponse.Conflict("La Matriz de Seguridad tiene una propuesta pendiente y no puede modificarse.");
        var lockedStatuses = new[]
        {
            CertificationCampaignStatuses.Running,
            CertificationCampaignStatuses.Scheduled,
            CertificationCampaignStatuses.Paused
        };
        var matrixToken = matrix.PublicId.ToString();
        var locked = await _db.CertificationCampaigns.AsNoTracking()
            .AnyAsync(x => lockedStatuses.Contains(x.Status) && x.ScopeJson.Contains(matrixToken), cancellationToken);
        return locked
            ? new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "security-matrix-in-active-certification",
                entity = ModelActionExecutionPolicies.SecurityMatrixEntityType,
                message = "La Matriz de Seguridad está bloqueada por una campaña de certificación activa."
            })
            : null;
    }

    public async Task DecorateMatrixDeletionStateAsync(
        IReadOnlyCollection<SecurityMatrix> matrices,
        CancellationToken cancellationToken = default
    )
    {
        var ids = matrices.Where(x => !x.IsDeleted).Select(x => x.Id).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        var pending = await CatalogDeletionDisplayQuery.Pending(_db, nameof(SecurityMatrix))
            .Where(x => ids.Contains(x.EntityId))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Select(x => new { x.EntityId, x.PublicId })
            .ToListAsync(cancellationToken);
        var taskByMatrix = pending
            .GroupBy(x => x.EntityId)
            .ToDictionary(x => x.Key, x => x.First().PublicId);

        foreach (var matrix in matrices)
        {
            matrix.DeletionPending = taskByMatrix.TryGetValue(matrix.Id, out var taskId);
            matrix.DeletionTaskId = matrix.DeletionPending ? taskId : null;
        }
    }

    internal async Task<UseCaseResponse> DeleteLocalSecurityMatrixAsync(Guid id, string? operationReason, Guid submissionKey, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(SecurityMatrix), ExecutionOperationTypes.Delete)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var result = await PrepareGovernedMatrixDeleteAsync(id, ct, reason, requirements, submissionKey);
        return await ((AccessChangeTaskApplicationService)RequireTaskService()).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalSecurityMatrixDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<SecurityMatrix>(_db, request,
            () => ApplyDeleteMatrixAsync(null, request.EntityId, null, ct, local: request), ct);

    private async Task<UseCaseResponse> PrepareGovernedMatrixDeleteAsync(
        Guid matrixId,
        CancellationToken cancellationToken,
        string? reason,
        OperationReasonRequirements requirements,
        Guid? submissionKey = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var matrix = await _db.SecurityMatrices.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == matrixId, ct);
            if (matrix is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Matriz de Seguridad.");
            }
            if (matrix.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = matrix.PublicId, reason = "already-deleted" });
            }

            var pendingTaskId = await PendingMatrixDeletionTaskIdAsync(matrix.Id, ct);
            if (pendingTaskId.HasValue)
            {
                return PendingMatrixDelete(matrix.PublicId, pendingTaskId.Value);
            }
            if (await HasLocalProposalAsync(matrix.Id, ct)
                || await GovernedCatalogCommand.PendingAsync(_db, nameof(SecurityMatrix), matrix.Id, ct))
                return UseCaseResponse.Conflict("La Matriz tiene otro cambio pendiente. Resuélvalo antes de eliminarla.");

            var blocked = await ValidateMatrixDeleteBlockersAsync(matrix, ct);
            if (blocked is not null)
            {
                return blocked;
            }

            var before = await MatrixSnapshotAsync(matrix, ct);
            var after = before with { IsDeleted = true };
            var permissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(SecurityMatrix), [ExecutionOperationTypes.Delete], ct);
            var response = await LocalCatalogDeletion.PrepareAsync(RequireTaskService(), matrix, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.SecurityMatrixEntityType,
                    matrix.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Matriz de Seguridad",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false, RequiredResourcePermissionKeys: permissions),
                ct);
            if (response.Value is AccessChangeTaskDto task)
            {
                if (submissionKey is null) await GovernedCommandApplicationCheckpoint.CaptureAsync<SecurityMatrix>(_db, task.InternalId, matrix.Id, ct);
                await _audit.WriteCapturedChangeAsync("RequestDelete", nameof(SecurityMatrix), matrix.PublicId,
                    before, after, context: new { TaskId = task.Id },
                    justification: reason ?? string.Empty, required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct);
            }
            return response;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteMatrixAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        ModelChangeRequest? local = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var matrix = publicId.HasValue
                ? await _db.SecurityMatrices.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.SecurityMatrices.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (matrix is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Matriz de Seguridad.");
            }
            await _db.Entry(matrix).ReloadAsync(ct);
            var task = executionQueueItemId.HasValue
                ? await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == executionQueueItemId.Value, ct) : null;
            var inherited = local is null ? null : ModelDefinitionApplication.FromRequest(local).OperationReason;
            var reasonContext = task is null ? inherited?.Context : OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La tarea no conserva la procedencia del Motivo.");
            var reason = task is null ? inherited?.Reason ?? operationReason : OperationReasonContextStorage.ReadReason(task.PayloadJson);
            GovernedCommandApplicationCheckpoint? checkpoint = null;
            if (executionQueueItemId.HasValue)
            {
                var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == executionQueueItemId
                    && x.EntityType == nameof(SecurityMatrix) && x.EntityId == matrix.Id && !x.IsDeleted, ct);
                checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, executionQueueItemId, nameof(SecurityMatrix), matrix.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle, snapshot.AfterJson, [ExecutionOperationTypes.Delete], ct);
                checkpoint.RequireOperations([ExecutionOperationTypes.Delete]);
                if (checkpoint.Applied) return UseCaseResponse.Ok(new { deleted = false, id = matrix.PublicId, reason = "already-applied" });
                checkpoint.RequireVersion(matrix.RowVersion);
            }
            else if (local is null && !matrix.IsDeleted)
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(SecurityMatrix), matrix.Id, ct);
            if (!executionQueueItemId.HasValue && await GovernedCatalogCommand.PendingAsync(_db, nameof(SecurityMatrix), matrix.Id, ct))
                return UseCaseResponse.Conflict("La Matriz tiene un cambio pendiente. Conserve su trabajo original antes de eliminarla.");
            if (matrix.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = matrix.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            var blocked = await ValidateMatrixDeleteBlockersAsync(matrix, ct);
            if (blocked is not null)
            {
                return blocked;
            }

            var before = await MatrixSnapshotAsync(matrix, ct);
            LocalCatalogDeletion.Require(local, matrix, before, before with { IsDeleted = true });
            matrix.IsDeleted = true;
            matrix.DeletedAt = DateTimeOffset.UtcNow;
            matrix.UpdatedAt = matrix.DeletedAt.Value;
            await _db.SaveChangesAsync(ct);

            var after = new { snapshot = before with { IsDeleted = true }, executionQueueItemId };
            const string message = "Se eliminó lógicamente la Matriz de Seguridad sin modificar sus versiones, filas, aprobaciones ni referencias históricas.";
            if (reasonContext is null)
                await _audit.WriteCapturedOperationReasonAsync("Delete", nameof(SecurityMatrix), matrix.PublicId,
                    oldValues: before, newValues: after, justification: reason ?? string.Empty, cancellationToken: ct,
                    module: "IAM", category: "Matrices", message: message);
            else
                await _audit.WriteOperationReasonAsync("Delete", nameof(SecurityMatrix), matrix.PublicId,
                    before, after, reason ?? string.Empty, reasonContext, ct, module: "IAM", category: "Matrices", message: message);

            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);

            await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, matrix, [ExecutionOperationTypes.Delete], ct, executionQueueItemId, request: local);

            return UseCaseResponse.Ok(new { deleted = true, id = matrix.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateMatrixDeleteBlockersAsync(
        SecurityMatrix matrix,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<MatrixDeleteBlocker>();
        if (matrix.IsBaseline)
        {
            blockers.Add(new MatrixDeleteBlocker(
                nameof(SecurityMatrix),
                nameof(SecurityMatrix.IsBaseline),
                1,
                new[] { matrix.PublicId }));
        }
        if (string.Equals(matrix.Status, SecurityMatrixStatuses.PendingApproval, StringComparison.OrdinalIgnoreCase))
        {
            blockers.Add(new MatrixDeleteBlocker(
                nameof(SecurityMatrix),
                nameof(SecurityMatrix.Status),
                1,
                new[] { matrix.PublicId }));
        }

        var terminalImportStatuses = new[]
        {
            MatrixImportStatuses.Committed,
            MatrixImportStatuses.Cancelled,
            MatrixImportStatuses.Failed
        };
        var openImports = await _db.MatrixImportBatches.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.MatrixId == matrix.Id
                        && !terminalImportStatuses.Contains(x.Status))
            .OrderBy(x => x.Id)
            .Select(x => x.PublicId)
            .Take(11)
            .ToListAsync(cancellationToken);
        if (openImports.Count > 0)
        {
            var count = await _db.MatrixImportBatches.AsNoTracking().IgnoreQueryFilters()
                .CountAsync(x => !x.IsDeleted
                                 && x.MatrixId == matrix.Id
                                 && !terminalImportStatuses.Contains(x.Status), cancellationToken);
            blockers.Add(new MatrixDeleteBlocker(
                nameof(MatrixImportBatch),
                nameof(MatrixImportBatch.MatrixId),
                count,
                openImports.Take(10).ToArray()));
        }

        var lockedCampaignStatuses = new[]
        {
            CertificationCampaignStatuses.Running,
            CertificationCampaignStatuses.Scheduled,
            CertificationCampaignStatuses.Paused
        };
        var matrixToken = matrix.PublicId.ToString();
        var activeCampaigns = await _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && lockedCampaignStatuses.Contains(x.Status)
                        && x.ScopeJson.Contains(matrixToken))
            .OrderBy(x => x.Id)
            .Select(x => x.PublicId)
            .Take(11)
            .ToListAsync(cancellationToken);
        if (activeCampaigns.Count > 0)
        {
            var count = await _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                .CountAsync(x => !x.IsDeleted
                                 && lockedCampaignStatuses.Contains(x.Status)
                                 && x.ScopeJson.Contains(matrixToken), cancellationToken);
            blockers.Add(new MatrixDeleteBlocker(
                nameof(CertificationCampaign),
                nameof(CertificationCampaign.ScopeJson),
                count,
                activeCampaigns.Take(10).ToArray()));
        }

        var versionIds = await _db.SecurityMatrixVersions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.SecurityMatrixId == matrix.Id)
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);
        var runningReconciliations = await _db.AccessReconciliationRuns.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.Status == "Running"
                        && (x.SecurityMatrixId == matrix.Id
                            || (x.SecurityMatrixVersionId.HasValue && versionIds.Contains(x.SecurityMatrixVersionId.Value))))
            .OrderBy(x => x.Id)
            .Select(x => x.PublicId)
            .Take(11)
            .ToListAsync(cancellationToken);
        if (runningReconciliations.Count > 0)
        {
            var count = await _db.AccessReconciliationRuns.AsNoTracking().IgnoreQueryFilters()
                .CountAsync(x => !x.IsDeleted
                                 && x.Status == "Running"
                                 && (x.SecurityMatrixId == matrix.Id
                                     || (x.SecurityMatrixVersionId.HasValue && versionIds.Contains(x.SecurityMatrixVersionId.Value))), cancellationToken);
            blockers.Add(new MatrixDeleteBlocker(
                nameof(AccessReconciliationRun),
                nameof(AccessReconciliationRun.SecurityMatrixId),
                count,
                runningReconciliations.Take(10).ToArray()));
        }

        if (blockers.Count == 0)
        {
            return null;
        }
        return new UseCaseResponse(UseCaseHttpStatus.Conflict, new
        {
            code = "security-matrix-delete-blocked",
            entity = ModelActionExecutionPolicies.SecurityMatrixEntityType,
            blockers,
            message = "La Matriz de Seguridad no puede eliminarse mientras sea la baseline activa, tenga una aprobación pendiente o mantenga importaciones, campañas o reconciliaciones activas."
        });
    }

    private async Task<Guid?> PendingMatrixDeletionTaskIdAsync(
        long matrixId,
        CancellationToken cancellationToken
    )
    {
        return await CatalogDeletionDisplayQuery.Pending(_db, nameof(SecurityMatrix))
            .Where(x => x.EntityId == matrixId)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Select(x => (Guid?)x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<SecurityMatrixSnapshot> MatrixSnapshotAsync(
        SecurityMatrix matrix,
        CancellationToken cancellationToken
    )
    {
        var matrixGroup = await _db.MatrixGroups.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == matrix.MatrixGroupId)
            .Select(x => new { x.PublicId, x.Code })
            .SingleAsync(cancellationToken);
        var technicalPlatformId = await PublicIdIgnoringFiltersAsync<TechnicalPlatform>(matrix.TechnicalPlatformId, cancellationToken);
        var businessApplicationId = await PublicIdIgnoringFiltersAsync<BusinessApplication>(matrix.BusinessApplicationId, cancellationToken);
        var organizationUnitId = await PublicIdIgnoringFiltersAsync<OrganizationUnit>(matrix.OrganizationUnitId, cancellationToken);
        var ownerPersonId = await PublicIdIgnoringFiltersAsync<Person>(matrix.OwnerPersonId, cancellationToken);
        var currentVersionId = await PublicIdIgnoringFiltersAsync<SecurityMatrixVersion>(matrix.CurrentVersionId, cancellationToken);
        var publishedVersionId = await PublicIdIgnoringFiltersAsync<SecurityMatrixVersion>(matrix.PublishedVersionId, cancellationToken);
        var versionIds = await _db.SecurityMatrixVersions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.SecurityMatrixId == matrix.Id)
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);
        var approvalCount = await _db.SecurityMatrixApprovals.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => x.SecurityMatrixId == matrix.Id, cancellationToken);
        var rowCount = versionIds.Length == 0
            ? 0
            : await _db.SecurityMatrixRows.AsNoTracking().IgnoreQueryFilters()
                .CountAsync(x => versionIds.Contains(x.SecurityMatrixVersionId), cancellationToken);
        var importCount = await _db.MatrixImportBatches.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => x.MatrixId == matrix.Id, cancellationToken);
        var reconciliationCount = await _db.AccessReconciliationRuns.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => x.SecurityMatrixId == matrix.Id
                             || (x.SecurityMatrixVersionId.HasValue && versionIds.Contains(x.SecurityMatrixVersionId.Value)), cancellationToken);
        return new SecurityMatrixSnapshot(
            matrix.PublicId,
            matrixGroup.PublicId,
            matrixGroup.Code,
            matrix.Code,
            matrix.Name,
            matrix.MatrixType,
            matrix.Status,
            technicalPlatformId,
            businessApplicationId,
            organizationUnitId,
            ownerPersonId,
            currentVersionId,
            publishedVersionId,
            matrix.IsBaseline,
            matrix.IsDeleted,
            versionIds.Length,
            rowCount,
            approvalCount,
            importCount,
            reconciliationCount);
    }

    private IAccessChangeTaskApplicationService RequireTaskService()
    {
        return _tasks ?? throw new InvalidOperationException("El servicio de tareas gobernadas no está disponible para la Matriz de Seguridad.");
    }

    private async Task<Guid?> PublicIdIgnoringFiltersAsync<TEntity>(
        long? internalId,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity

    {
        return internalId.HasValue
            ? await _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == internalId.Value)
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(cancellationToken)
            : null;
    }

    private static UseCaseResponse PendingMatrixDelete(
        Guid id,
        Guid taskId
    )
    {
        return new(UseCaseHttpStatus.Conflict, new
        {
            code = "entity-delete-pending",
            entity = ModelActionExecutionPolicies.SecurityMatrixEntityType,
            id,
            deletionTaskId = taskId,
            message = "La Matriz de Seguridad ya tiene una eliminación pendiente."
        });
    }

    private sealed record MatrixDeleteBlocker(
        string Entity,
        string Field,
        int Count,
        IReadOnlyList<Guid> SampleIds
    );

    private sealed record SecurityMatrixSnapshot(
        Guid Id,
        Guid MatrixGroupId,
        string MatrixGroupCode,
        string Code,
        string Name,
        string MatrixType,
        string Status,
        Guid? TechnicalPlatformId,
        Guid? BusinessApplicationId,
        Guid? OrganizationUnitId,
        Guid? OwnerPersonId,
        Guid? CurrentVersionId,
        Guid? PublishedVersionId,
        bool IsBaseline,
        bool IsDeleted,
        int VersionCount,
        int RowCount,
        int ApprovalCount,
        int ImportCount,
        int ReconciliationCount
    );

    public async Task<SecurityMatrixVersionResponse> CreateVersionAsync(
        Guid matrixId,
        string changeSummary,
        CancellationToken cancellationToken = default
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var matrix = await ResolveMatrixAsync(matrixId, ct)
                ?? throw new InvalidOperationException("Matriz no encontrada.");

            await _db.Entry(matrix).ReloadAsync(ct);
            await EnsureMatrixIsNotLockedAsync(matrix.PublicId, ct);
            await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(SecurityMatrix), matrix.Id, ct);

            var lastVersion = await _db.SecurityMatrixVersions
                .Where(x => x.SecurityMatrixId == matrix.Id)
                .OrderByDescending(x => x.VersionNumber)
                .FirstOrDefaultAsync(ct);

            var version = new SecurityMatrixVersion
            {
                SecurityMatrixId = matrix.Id,
                VersionNumber = (lastVersion?.VersionNumber ?? 0) + 1,
                Status = SecurityMatrixVersionStatuses.Draft,
                CreatedFromVersionId = matrix.CurrentVersionId,
                ChangeSummary = string.IsNullOrWhiteSpace(changeSummary) ? "Nueva versión" : changeSummary.Trim(),
                DefinitionJson = JsonSerializer.Serialize(await SecurityMatrixDefinitionProjection.CurrentAsync(_db, matrix, ct), GovernedCatalogCommand.Json),
                RowCount = 0,
                Hash = ComputeHash(matrix.PublicId, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString())
            };

            matrix.Status = SecurityMatrixStatuses.Draft;
            // La versión publicada y su baseline siguen vigentes mientras se prepara el borrador.
            _db.SecurityMatrixVersions.Add(version);
            await _db.SaveChangesAsync(ct);
            matrix.CurrentVersionId = version.Id;
            await _db.SaveChangesAsync(ct);
            await _audit.WriteAsync("CreateMatrixVersion", nameof(SecurityMatrix), matrix.PublicId, newValues: version, cancellationToken: ct);
            return await _boundary.ToVersionResponseAsync(version, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<UseCaseResponse> SubmitForApprovalAsync(
        Guid matrixId,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var (matrix, version) = await GetMatrixAndCurrentVersionAsync(matrixId, ct);
            if (matrix is null || version is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Matriz de Seguridad o su versión actual.");
            }
            await EnsureMatrixIsNotLockedAsync(matrix.PublicId, ct);
            if (version.Status == SecurityMatrixVersionStatuses.Published)
            {
                return UseCaseResponse.Conflict("Una versión publicada no puede solicitarse nuevamente.");
            }

            var effectiveDefinition = await SecurityMatrixDefinitionProjection.EffectiveAsync(_db, matrix, ct);
            if (string.IsNullOrWhiteSpace(version.DefinitionJson))
                version.DefinitionJson = JsonSerializer.Serialize(effectiveDefinition, GovernedCatalogCommand.Json);
            await _db.SaveChangesAsync(ct);
            var proposedDefinition = GovernedModelDefinitionJson.Read<SecurityMatrixHeaderDefinition>(version.DefinitionJson, "El cambio no conserva una definición aprobada válida.", GovernedCatalogCommand.Json);
            var contentHash = await ComputeVersionContentHashAsync(version.Id, ct);
            var rowCount = await _db.SecurityMatrixRows.AsNoTracking()
                .CountAsync(x => x.SecurityMatrixVersionId == version.Id, ct);
            version.Hash = contentHash;
            version.RowCount = rowCount;
            var publishedVersion = matrix.PublishedVersionId.HasValue
                ? await _db.SecurityMatrixVersions.AsNoTracking().SingleAsync(x => x.Id == matrix.PublishedVersionId, ct) : null;
            var before = new SecurityMatrixPublicationSnapshot(matrix.PublicId,
                publishedVersion?.PublicId ?? Guid.Empty, publishedVersion?.VersionNumber ?? 0,
                publishedVersion?.Hash ?? string.Empty, publishedVersion?.RowCount ?? 0,
                publishedVersion?.Status ?? SecurityMatrixVersionStatuses.Draft)
            { Definition = effectiveDefinition, IsBaseline = matrix.IsBaseline, PublishedVersionId = publishedVersion?.PublicId };
            var after = new SecurityMatrixPublicationSnapshot(matrix.PublicId, version.PublicId, version.VersionNumber,
                contentHash, rowCount, SecurityMatrixVersionStatuses.Published)
            { Definition = proposedDefinition, IsBaseline = true, PublishedVersionId = version.PublicId };
            string[] operations = [ExecutionOperationTypes.PublishVersion];
            var permissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(SecurityMatrix), operations, ct);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                operations.Select(operation => new ModelChangePolicyScope(nameof(SecurityMatrix), operation)).ToArray(), false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            var taskResponse = await RequireTaskService().PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.SecurityMatrixEntityType,
                    matrix.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    ExecutionOperationTypes.PublishVersion,
                    $"Publicar versión {version.VersionNumber} de la Matriz de Seguridad {matrix.Code}",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false,
                    Resources:
                    [
                        new AccessChangeExecutionResource(
                            $"security-matrix-publication:{matrix.PublicId:N}",
                            $"la publicación de la Matriz de Seguridad {matrix.Code}")
                    ],
                    OperationVariant: "MatrixPublication", ModelDefinitionJson: JsonSerializer.Serialize(after),
                    OperationTypes: operations, RequiredResourcePermissionKeys: permissions),
                ct);
            if ((int)taskResponse.Status >= 400 || taskResponse.Value is not AccessChangeTaskDto task)
            {
                return taskResponse;
            }

            var submitterId = await RequireCurrentActiveSysUserIdAsync(ct);
            var approved = IsApprovedTask(task);
            version.Status = approved ? SecurityMatrixVersionStatuses.Approved : SecurityMatrixVersionStatuses.PendingApproval;
            version.SubmittedAt = DateTimeOffset.UtcNow;
            version.SubmittedBySysUserId = submitterId;
            version.ApprovedAt = approved ? DateTimeOffset.UtcNow : null;
            version.ApprovedBySysUserId = null;
            matrix.Status = version.Status;
            await _db.SaveChangesAsync(ct);
            var registeredTaskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
            await GovernedCommandApplicationCheckpoint.CaptureAsync<SecurityMatrix>(_db, registeredTaskId, matrix.Id, ct);
            await _audit.WriteCapturedChangeAsync(
                "RequestMatrixVersionPublication",
                nameof(SecurityMatrix),
                matrix.PublicId,
                before,
                after,
                new { taskId = task.Id, task.Status },
                justification: reason ?? string.Empty,
                required: requirements.EffectiveMode == OperationReasonMode.Required,
                cancellationToken: ct);
            return new UseCaseResponse(taskResponse.Status, task);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<UseCaseResponse> ApproveAsync(
        Guid matrixId,
        string comment,
        CancellationToken cancellationToken = default
    )
    {
        var (matrix, version) = await GetMatrixAndCurrentVersionAsync(matrixId, cancellationToken);
        if (matrix is null || version is null)
        {
            return UseCaseResponse.NotFound("No se encontró la Matriz de Seguridad o su versión actual.");
        }
        await EnsureMatrixIsNotLockedAsync(matrix.PublicId, cancellationToken, allowPublicationTask: true);
        var task = await PendingMatrixPublicationTaskAsync(matrix.Id, cancellationToken);
        if (task is null || !PublicationTaskTargetsVersion(task, version.PublicId))
        {
            return UseCaseResponse.Conflict("La versión actual no tiene una solicitud de publicación pendiente.");
        }
        return await RequireTaskService().ApproveAsync(
            task.PublicId,
            new AccessChangeApprovalDecisionRequest(comment),
            cancellationToken);
    }

    public async Task<UseCaseResponse> RejectAsync(
        Guid matrixId,
        string comment,
        CancellationToken cancellationToken = default
    )
    {
        var (matrix, version) = await GetMatrixAndCurrentVersionAsync(matrixId, cancellationToken);
        if (matrix is null || version is null)
        {
            return UseCaseResponse.NotFound("No se encontró la Matriz de Seguridad o su versión actual.");
        }
        await EnsureMatrixIsNotLockedAsync(matrix.PublicId, cancellationToken, allowPublicationTask: true);
        var task = await PendingMatrixPublicationTaskAsync(matrix.Id, cancellationToken);
        if (task is null || !PublicationTaskTargetsVersion(task, version.PublicId))
        {
            return UseCaseResponse.Conflict("La versión actual no tiene una solicitud de publicación pendiente.");
        }
        return await RequireTaskService().RejectAsync(
            task.PublicId,
            new AccessChangeApprovalDecisionRequest(comment),
            cancellationToken);
    }

    public async Task<UseCaseResponse> PublishAsync(
        Guid matrixId,
        CancellationToken cancellationToken = default
    )
    {
        var (matrix, version) = await GetMatrixAndCurrentVersionAsync(matrixId, cancellationToken);
        if (matrix is null || version is null)
        {
            return UseCaseResponse.NotFound("No se encontró la Matriz de Seguridad o su versión actual.");
        }
        await EnsureMatrixIsNotLockedAsync(matrix.PublicId, cancellationToken, allowPublicationTask: true);
        var task = await PendingMatrixPublicationTaskAsync(matrix.Id, cancellationToken);
        if (task is null || !PublicationTaskTargetsVersion(task, version.PublicId))
        {
            return UseCaseResponse.Conflict("La versión actual no tiene una solicitud de publicación activa.");
        }
        if (task.Status == ExecutionQueueStatuses.Queued
            || task.Status == ExecutionQueueStatuses.Scheduled
            || task.Status == ExecutionQueueStatuses.Retry
            || task.Status == ExecutionQueueStatuses.Running)
        {
            return UseCaseResponse.Accepted(new
            {
                publicationTaskId = task.PublicId,
                task.Status,
                message = "La publicación ya fue despachada al Worker."
            });
        }
        return await RequireTaskService().ApplyNowAsync(
            new AccessChangeTaskSelectionRequest(new[] { task.PublicId }),
            cancellationToken);
    }

    private async Task<UseCaseResponse> ApplyPublishVersionAsync(
        long matrixInternalId,
        long executionQueueItemId,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == executionQueueItemId && !x.IsDeleted, ct);
            if (task is null
                || task.JobType != ExecutionQueueTypes.OperationalCatalogLifecycle
                || task.Status != ExecutionQueueStatuses.Running
                || task.EntityId != matrixInternalId
                || !string.Equals(task.EntityType, ModelActionExecutionPolicies.SecurityMatrixEntityType, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(task.OperationType, ExecutionOperationTypes.PublishVersion, StringComparison.OrdinalIgnoreCase))
            {
                return UseCaseResponse.Conflict("La tarea no identifica una publicación válida de Matriz de Seguridad.");
            }
            if (await ModelChangeAdmissionGuard.EarlierPublicationAsync(_db, task, ct) is not null)
                return UseCaseResponse.Conflict("Hay una publicación anterior que debe resolverse o revisarse antes de reemplazar la base.");
            var registeredSnapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleOrDefaultAsync(x => x.ExecutionQueueItemId == task.Id && !x.IsDeleted, ct);
            if (registeredSnapshot is null) return UseCaseResponse.Conflict("La publicación no conserva su fotografía aprobada.");
            GovernedCommandApplicationCheckpoint checkpoint;
            try
            {
                checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, task.Id, nameof(SecurityMatrix), matrixInternalId,
                    ExecutionQueueTypes.OperationalCatalogLifecycle, registeredSnapshot.AfterJson,
                    [ExecutionOperationTypes.PublishVersion], ct);
                checkpoint.RequireOperations([ExecutionOperationTypes.PublishVersion]);
            }
            catch (InvalidOperationException error) { return UseCaseResponse.Conflict(error.Message); }
            var target = ReadPublicationSnapshot(task.PayloadJson)
                ?? throw new InvalidOperationException("La tarea no conserva la versión y el hash aprobados.");
            var matrix = await _db.SecurityMatrices.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == matrixInternalId && !x.IsDeleted, ct);
            if (matrix is null || matrix.PublicId != target.MatrixId)
            {
                return UseCaseResponse.NotFound("No se encontró la Matriz de Seguridad congelada en la tarea.");
            }
            await _db.Entry(matrix).ReloadAsync(ct);
            var version = await _db.SecurityMatrixVersions.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == target.VersionId
                                          && x.SecurityMatrixId == matrix.Id
                                          && !x.IsDeleted, ct);
            if (version is null)
            {
                return UseCaseResponse.NotFound("No se encontró la versión de Matriz congelada en la tarea.");
            }
            await _db.Entry(version).ReloadAsync(ct);
            if (checkpoint.Applied)
                return UseCaseResponse.Ok(new { published = false, reason = "already-published", matrixId = matrix.PublicId, versionId = version.PublicId, executionQueueItemId = task.PublicId });
            var original = JsonSerializer.Deserialize<SecurityMatrixPublicationSnapshot>(registeredSnapshot.BeforeJson)!;
            var actualDefinition = await SecurityMatrixDefinitionProjection.EffectiveAsync(_db, matrix, ct);
            var actualPublishedId = matrix.PublishedVersionId.HasValue
                ? await _db.SecurityMatrixVersions.AsNoTracking().Where(x => x.Id == matrix.PublishedVersionId).Select(x => (Guid?)x.PublicId).SingleAsync(ct) : null;
            if (original.Definition is null || JsonSerializer.Serialize(original.Definition, GovernedCatalogCommand.Json) != JsonSerializer.Serialize(actualDefinition, GovernedCatalogCommand.Json))
                return UseCaseResponse.Conflict("La definición efectiva cambió después de solicitar la publicación.");
            if (matrix.IsBaseline != original.IsBaseline || actualPublishedId != original.PublishedVersionId)
                return UseCaseResponse.Conflict("La baseline vigente cambió después de solicitar la publicación.");
            if (matrix.CurrentVersionId != version.Id)
            {
                return UseCaseResponse.Conflict("La versión aprobada ya no es la versión actual de la Matriz.");
            }

            var actualHash = await ComputeVersionContentHashAsync(version.Id, ct);
            var actualRowCount = await _db.SecurityMatrixRows.AsNoTracking()
                .CountAsync(x => x.SecurityMatrixVersionId == version.Id, ct);
            if (!string.Equals(target.ContentHash, actualHash, StringComparison.Ordinal)
                || !string.Equals(version.Hash, target.ContentHash, StringComparison.Ordinal)
                || target.RowCount != actualRowCount
                || target.VersionNumber != version.VersionNumber)
            {
                return UseCaseResponse.Conflict("El contenido de la versión cambió después de solicitar su publicación. La tarea aprobada quedó inválida.");
            }

            await EnsureMatrixHasNoCertificationLockAsync(matrix.PublicId, ct);
            if (target.Definition is null) return UseCaseResponse.Conflict("La publicación no conserva la cabecera aprobada.");
            var proposed = await _boundary.ResolveMatrixWriteAsync(target.Definition.ToRequest(), ct);
            if (proposed.Status != OperationStatus.Success) return UseCaseResponse.Conflict(proposed.Error ?? "La cabecera aprobada ya no es válida.");
            SecurityMatrixDefinitionProjection.Apply(matrix, proposed.Value!);
            var sameScopeMatrices = await _db.SecurityMatrices
                .Where(x => x.Id != matrix.Id
                            && x.MatrixType == matrix.MatrixType
                            && x.TechnicalPlatformId == matrix.TechnicalPlatformId
                            && x.BusinessApplicationId == matrix.BusinessApplicationId
                            && x.OrganizationUnitId == matrix.OrganizationUnitId)
                .ToListAsync(ct);
            foreach (var sameScopeMatrix in sameScopeMatrices)
                await EnsureMatrixHasNoCertificationLockAsync(sameScopeMatrix.PublicId, ct);
            foreach (var sameScopeMatrix in sameScopeMatrices)
            {
                sameScopeMatrix.IsBaseline = false;
                if (sameScopeMatrix.PublishedVersionId.HasValue && sameScopeMatrix.CurrentVersionId == sameScopeMatrix.PublishedVersionId)
                    sameScopeMatrix.Status = SecurityMatrixStatuses.Obsolete;
            }

            var previousPublishedVersions = await _db.SecurityMatrixVersions
                .Where(x => x.SecurityMatrixId == matrix.Id
                            && x.Id != version.Id
                            && x.Status == SecurityMatrixVersionStatuses.Published)
                .ToListAsync(ct);
            foreach (var previous in previousPublishedVersions)
            {
                previous.Status = SecurityMatrixVersionStatuses.Archived;
            }

            var publishedAt = DateTimeOffset.UtcNow;
            version.Status = SecurityMatrixVersionStatuses.Published;
            version.PublishedAt = publishedAt;
            version.PublishedBySysUserId = version.SubmittedBySysUserId;
            matrix.Status = SecurityMatrixStatuses.Published;
            matrix.PublishedVersionId = version.Id;
            matrix.IsBaseline = true;
            matrix.EffectiveFrom ??= publishedAt;
            await _db.SaveChangesAsync(ct);
            var reasonContext = OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La publicación no conserva la procedencia del Motivo.");
            await _audit.WriteOperationReasonAsync(
                "PublishMatrixVersion",
                nameof(SecurityMatrix),
                matrix.PublicId,
                oldValues: null,
                newValues: new
                {
                    versionId = version.PublicId,
                    version.VersionNumber,
                    contentHash = actualHash,
                    executionQueueItemId = task.PublicId
                },
                justification: OperationReasonContextStorage.ReadReason(task.PayloadJson),
                context: reasonContext,
                cancellationToken: ct);
            await checkpoint.CompleteAsync(_db, [], ct);
            return UseCaseResponse.Ok(new
            {
                published = true,
                matrixId = matrix.PublicId,
                versionId = version.PublicId,
                contentHash = actualHash,
                executionQueueItemId = task.PublicId
            });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<object?> CompareVersionsAsync(
        Guid matrixId,
        Guid? fromVersionId,
        Guid? toVersionId,
        CancellationToken cancellationToken = default
    )
    {
        var matrix = await ResolveMatrixAsync(matrixId, cancellationToken);
        if (matrix is null)
        {
            return null;
        }

        var versions = await _db.SecurityMatrixVersions.AsNoTracking()
            .Where(x => x.SecurityMatrixId == matrix.Id)
            .OrderByDescending(x => x.VersionNumber)
            .ToListAsync(cancellationToken);

        if (versions.Count == 0)
        {
            return null;
        }

        var toVersion = toVersionId is null ? versions.First() : versions.FirstOrDefault(x => x.PublicId == toVersionId.Value);
        var fromVersion = fromVersionId is null ? versions.Skip(1).FirstOrDefault() : versions.FirstOrDefault(x => x.PublicId == fromVersionId.Value);

        if (toVersion is null || fromVersion is null)
        {
            return new { matrixId = matrix.PublicId, message = "No hay dos versiones para comparar.", versions = versions.Select(v => new { id = v.PublicId, v.VersionNumber, v.Status }) };
        }

        var fromRows = await _db.SecurityMatrixRows.AsNoTracking().Where(x => x.SecurityMatrixVersionId == fromVersion.Id).ToListAsync(cancellationToken);
        var toRows = await _db.SecurityMatrixRows.AsNoTracking().Where(x => x.SecurityMatrixVersionId == toVersion.Id).ToListAsync(cancellationToken);

        static string Key(
            SecurityMatrixRow row
        )
        {
            return $"{row.PersonId}|{row.AccountId}|{row.TechnicalPlatformId}|{row.BusinessApplicationId}|{row.TechnicalRoleId}|{row.TechnicalPermissionId}|{row.ExpectedAccessType}";
        }
        var fromKeys = fromRows.Select(Key).ToHashSet();
        var toKeys = toRows.Select(Key).ToHashSet();

        return new
        {
            matrixId = matrix.PublicId,
            fromVersion = new { id = fromVersion.PublicId, fromVersion.VersionNumber, fromVersion.Status, fromVersion.RowCount },
            toVersion = new { id = toVersion.PublicId, toVersion.VersionNumber, toVersion.Status, toVersion.RowCount },
            addedRows = toKeys.Except(fromKeys).Count(),
            removedRows = fromKeys.Except(toKeys).Count(),
            unchangedRows = toKeys.Intersect(fromKeys).Count()
        };
    }

    private async Task<(SecurityMatrix? Matrix, SecurityMatrixVersion? Version)> GetMatrixAndCurrentVersionAsync(
        Guid matrixId,
        CancellationToken cancellationToken
    )
    {
        var matrix = await ResolveMatrixAsync(matrixId, cancellationToken);
        if (matrix is null)
        {
            return (null, null);
        }

        var version = matrix.CurrentVersionId is null
            ? await _db.SecurityMatrixVersions.Where(x => x.SecurityMatrixId == matrix.Id).OrderByDescending(x => x.VersionNumber).FirstOrDefaultAsync(cancellationToken)
            : await _db.SecurityMatrixVersions.FirstOrDefaultAsync(
                x => x.Id == matrix.CurrentVersionId.Value && x.SecurityMatrixId == matrix.Id,
                cancellationToken);
        if (version is not null) await _db.Entry(version).ReloadAsync(cancellationToken);
        return (matrix, version);
    }

    private async Task<SecurityMatrix?> ResolveMatrixAsync(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var matrix = await _db.SecurityMatrices.FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (matrix is not null) await _db.Entry(matrix).ReloadAsync(cancellationToken);
        return matrix;
    }

    private async Task<long> RequireCurrentActiveSysUserIdAsync(
        CancellationToken cancellationToken
    )
    {
        if (_currentSysUser.SysUserPublicId is null)
        {
            throw new UnauthorizedAccessException("Se requiere un Usuario del Sistema autenticado y activo.");
        }

        var sysUserId = await _db.SysUsers.AsNoTracking()
            .Where(x => x.PublicId == _currentSysUser.SysUserPublicId.Value && x.IsActive)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return sysUserId
            ?? throw new UnauthorizedAccessException("Se requiere un Usuario del Sistema autenticado y activo.");
    }

    private async Task EnsureMatrixIsNotLockedAsync(
        Guid matrixPublicId,
        CancellationToken cancellationToken,
        bool allowPublicationTask = false
    )
    {
        var matrixId = await _db.SecurityMatrices.AsNoTracking()
            .Where(x => x.PublicId == matrixPublicId)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (matrixId.HasValue && await HasLocalProposalAsync(matrixId.Value, cancellationToken))
            throw new InvalidOperationException("Complete o retire la propuesta de la Matriz antes de modificarla o publicarla.");
        if (matrixId.HasValue && await PendingMatrixDeletionTaskIdAsync(matrixId.Value, cancellationToken) is { } deletionTaskId)
        {
            throw new InvalidOperationException($"La Matriz de Seguridad tiene una eliminación pendiente ({deletionTaskId}) y no puede modificarse, aprobarse ni publicarse.");
        }

        if (!allowPublicationTask
            && matrixId.HasValue
            && await PendingMatrixPublicationTaskAsync(matrixId.Value, cancellationToken) is { } publicationTask)
        {
            throw new InvalidOperationException($"La Matriz de Seguridad tiene una publicación en curso ({publicationTask.PublicId}) y no puede modificarse.");
        }

        if (matrixId.HasValue && await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .AnyAsync(x => !x.IsDeleted && x.EntityType == nameof(SecurityMatrix) && x.EntityId == matrixId.Value
                && x.OperationType == ExecutionOperationTypes.UpdateAttributes
                && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Retry || x.Status == ExecutionQueueStatuses.Failed), cancellationToken))
            throw new InvalidOperationException("La definición de la Matriz tiene un cambio pendiente y no puede modificarse.");
        await EnsureMatrixHasNoCertificationLockAsync(matrixPublicId, cancellationToken);
    }

    private async Task EnsureMatrixHasNoCertificationLockAsync(
        Guid matrixPublicId,
        CancellationToken cancellationToken
    )
    {
        var matrixToken = matrixPublicId.ToString();
        var lockedStatuses = new[] { CertificationCampaignStatuses.Running, CertificationCampaignStatuses.Scheduled, CertificationCampaignStatuses.Paused };
        var locked = await _db.CertificationCampaigns.AsNoTracking().AnyAsync(x => lockedStatuses.Contains(x.Status) && x.ScopeJson.Contains(matrixToken), cancellationToken);
        if (locked)
        {
            throw new InvalidOperationException("La matriz está bloqueada porque existe una campaña de certificación en curso usando esta matriz. Cierre o cancele la campaña antes de modificar, aprobar o publicar la matriz.");
        }
    }

    private Task<ExecutionQueueItem?> PendingMatrixPublicationTaskAsync(
        long matrixId,
        CancellationToken cancellationToken
    )
    {
        return ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.SecurityMatrixEntityType
                        && x.OperationType == ExecutionOperationTypes.PublishVersion
                        && x.EntityId == matrixId
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running
                            || x.Status == ExecutionQueueStatuses.Failed))
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<string> ComputeVersionContentHashAsync(
        long versionId,
        CancellationToken cancellationToken
    )
    {
        var rows = await _db.SecurityMatrixRows.AsNoTracking()
            .Where(x => x.SecurityMatrixVersionId == versionId)
            .OrderBy(x => x.RowNumber)
            .ThenBy(x => x.Id)
            .Select(x => new
            {
                x.RowNumber,
                x.PersonId,
                x.AccountId,
                x.TechnicalPlatformId,
                x.BusinessApplicationId,
                x.OrganizationUnitId,
                x.PositionId,
                x.TechnicalAccessResourceId,
                x.TechnicalRoleId,
                x.TechnicalPermissionId,
                x.ExpectedAccessType,
                x.ValidFrom,
                x.ValidTo,
                x.SourceFile,
                x.SourceSheet,
                x.MatrixPattern,
                x.DynamicValuesJson,
                x.Status
            })
            .ToListAsync(cancellationToken);
        var definition = await _db.SecurityMatrixVersions.AsNoTracking().Where(x => x.Id == versionId).Select(x => x.DefinitionJson).SingleAsync(cancellationToken);
        var canonical = JsonSerializer.Serialize(new { Definition = definition, Rows = rows });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static bool IsApprovedTask(AccessChangeTaskDto task)
    {
        return IsApprovedResult(task.ResultJson);
    }

    private static bool IsApprovedResult(string resultJson)
    {
        if (string.IsNullOrWhiteSpace(resultJson))
        {
            return false;
        }
        try
        {
            using var document = JsonDocument.Parse(resultJson);
            return document.RootElement.TryGetProperty("approved", out var approved)
                   && approved.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool PublicationTaskTargetsVersion(
        ExecutionQueueItem task,
        Guid versionId
    )
    {
        return ReadPublicationSnapshot(task.PayloadJson)?.VersionId == versionId;
    }

    private static SecurityMatrixPublicationSnapshot? ReadPublicationSnapshot(string payloadJson)
    {
        try
        {
            using var payload = JsonDocument.Parse(payloadJson);
            if (!payload.RootElement.TryGetProperty("afterJson", out var afterJson)
                || afterJson.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(afterJson.GetString()))
            {
                return null;
            }
            return JsonSerializer.Deserialize<SecurityMatrixPublicationSnapshot>(
                afterJson.GetString()!,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ComputeHash(
        Guid matrixPublicId,
        string seed
    )
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{matrixPublicId:N}:{seed}"));
        return Convert.ToHexString(bytes);
    }
}
