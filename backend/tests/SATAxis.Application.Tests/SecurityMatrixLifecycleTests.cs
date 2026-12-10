using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed class SecurityMatrixLifecycleTests
{
    private static long _nextMatrixId = 1000;

    [Fact]
    public async Task VersionPublicationUsesTheActionPolicyAndTheWorkerAppliesTheFrozenHash()
    {
        var requester = new TestCurrentSysUserService("solicitante-matriz");
        await using var db = CreateDbContext(requester);
        var approver = new SysUser
        {
            Username = "aprobador-matriz",
            DisplayName = "Aprobador Matriz",
            IsActive = true
        };
        var requesterUser = new SysUser
        {
            PublicId = requester.SysUserPublicId!.Value,
            Username = requester.Username,
            DisplayName = "Solicitante Matriz",
            IsActive = true
        };
        var administratorRole = new SysRole
        {
            Code = SysRoleCodes.SuperAdministrator,
            Name = "Administrador",
            IsActive = true
        };
        db.AddInitialRoleGrants(administratorRole);
        db.AddRange(requesterUser, approver, administratorRole);
        await db.SaveChangesAsync();
        requester.SysUserId = requesterUser.Id;
        db.AddRange(
            new SysUserRole { SysUserId = requesterUser.Id, SysRoleId = administratorRole.Id },
            new SysUserRole { SysUserId = approver.Id, SysRoleId = administratorRole.Id },
            new ActionGovernancePolicy
            {
                Code = "MATRIX_PUBLISH_APPROVAL",
                Name = "Publicar Matriz con aprobación",
                EntityType = ModelActionExecutionPolicies.SecurityMatrixEntityType,
                OperationType = ExecutionOperationTypes.PublishVersion,
                ExecutionMode = ActionExecutionModes.Governed,
                RequiredApprovalCount = 1,
                ApprovalLevels = [new ApprovalLevelDefinition { UserId = approver.PublicId }],
                Status = GovernancePolicyStatuses.Active
            });

        var matrix = CreateMatrix("MATRIX-PUBLISH");
        db.SecurityMatrices.Add(matrix);
        await db.SaveChangesAsync();
        var supersededMatrix = CreateMatrix("MATRIX-SUPERSEDED");
        supersededMatrix.Status = SecurityMatrixStatuses.Published;
        supersededMatrix.IsBaseline = true;
        db.SecurityMatrices.Add(supersededMatrix);
        var previousVersion = new SecurityMatrixVersion
        {
            SecurityMatrixId = matrix.Id,
            VersionNumber = 0,
            Status = SecurityMatrixVersionStatuses.Published,
            ChangeSummary = "Versión publicada anterior"
        };
        db.SecurityMatrixVersions.Add(previousVersion);
        await db.SaveChangesAsync();
        var supersededVersion = new SecurityMatrixVersion
        {
            Id = 100001,
            SecurityMatrixId = supersededMatrix.Id,
            VersionNumber = 1,
            Status = SecurityMatrixVersionStatuses.Published
        };
        db.SecurityMatrixVersions.Add(supersededVersion);
        await db.SaveChangesAsync();
        supersededMatrix.CurrentVersionId = supersededVersion.Id;
        supersededMatrix.PublishedVersionId = supersededVersion.Id;
        var version = new SecurityMatrixVersion
        {
            SecurityMatrixId = matrix.Id,
            VersionNumber = 1,
            Status = SecurityMatrixVersionStatuses.Loaded,
            ChangeSummary = "Versión a publicar"
        };
        db.SecurityMatrixVersions.Add(version);
        await db.SaveChangesAsync();
        db.SecurityMatrixRows.Add(new SecurityMatrixRow
        {
            SecurityMatrixVersionId = version.Id,
            RowNumber = 1,
            ExpectedAccessType = "Allowed",
            MatrixPattern = "ByUser",
            DynamicValuesJson = "{\"usuario\":\"uno\"}",
            Status = "Active"
        });
        matrix.CurrentVersionId = version.Id;
        matrix.PublishedVersionId = previousVersion.Id;
        matrix.Status = SecurityMatrixStatuses.Loaded;
        await db.SaveChangesAsync();

        var requesterTasks = new AccessChangeTaskApplicationService(db, requester);
        var matrixService = new SecurityMatrixService(
            db,
            requester,
            new NoOpAuditWriter(),
            new MatrixPublicBoundaryService(db),
            requesterTasks);

        var requested = await matrixService.SubmitForApprovalAsync(matrix.PublicId, operationReason: "Publicar matriz");

        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var task = await db.ExecutionQueueItems.SingleAsync(x =>
            x.EntityType == ModelActionExecutionPolicies.SecurityMatrixEntityType
            && x.OperationType == ExecutionOperationTypes.PublishVersion);
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        using (var payload = JsonDocument.Parse(task.PayloadJson))
        {
            Assert.Equal(1, payload.RootElement.GetProperty("requiredApprovalCount").GetInt32());
            Assert.False(payload.RootElement.TryGetProperty("requiresApproval", out _));
        }
        Assert.Equal(SecurityMatrixVersionStatuses.PendingApproval, version.Status);
        Assert.False(string.IsNullOrWhiteSpace(version.Hash));

        var approverCurrent = new TestCurrentSysUserService("aprobador-matriz", approver.PublicId)
        {
            SysUserId = approver.Id
        };
        var approverTasks = new AccessChangeTaskApplicationService(db, approverCurrent);
        var approved = await approverTasks.ApproveAsync(
            task.PublicId,
            new AccessChangeApprovalDecisionRequest("Contenido revisado"));

        Assert.Equal(UseCaseHttpStatus.Ok, approved.Status);
        Assert.Equal(SecurityMatrixVersionStatuses.Approved, version.Status);
        Assert.Equal(approver.Id, version.ApprovedBySysUserId);

        var queued = await approverTasks.ApplyNowAsync(
            new AccessChangeTaskSelectionRequest(new[] { task.PublicId }));
        Assert.Equal(UseCaseHttpStatus.Ok, queued.Status);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var unapprovedRow = new SecurityMatrixRow
        {
            SecurityMatrixVersionId = version.Id,
            RowNumber = 2,
            ExpectedAccessType = "Allowed",
            MatrixPattern = "ByUser",
            DynamicValuesJson = "{\"usuario\":\"dos\"}",
            Status = "Active"
        };
        db.SecurityMatrixRows.Add(unapprovedRow);
        await db.SaveChangesAsync();
        var blocked = await matrixService.ApplyPublishVersionByInternalIdAsync(matrix.Id, task.Id);
        Assert.Equal(UseCaseHttpStatus.Conflict, blocked.Status);
        Assert.NotEqual(SecurityMatrixVersionStatuses.Published, version.Status);

        db.SecurityMatrixRows.Remove(unapprovedRow);
        await db.SaveChangesAsync();
        var queueItem = await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id);
        var handler = new AccessImpactQueueJobHandler(
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            securityMatrices: matrixService);
        var applied = await handler.HandleAsync(
            new ExecutionQueueJobContext(
                queueItem!,
                QueuePayload.Parse(queueItem!.PayloadJson),
                new TestQueueRuntime()),
            CancellationToken.None);

        Assert.NotNull(applied);
        Assert.Equal(SecurityMatrixVersionStatuses.Published, version.Status);
        Assert.Equal(SecurityMatrixVersionStatuses.Archived, previousVersion.Status);
        Assert.Equal(SecurityMatrixStatuses.Obsolete, supersededMatrix.Status);
        Assert.Equal(version.Id, matrix.PublishedVersionId);
        Assert.True(matrix.IsBaseline);
    }

    [Fact]
    public void MatrixAndVersionStatusesKeepDifferentHistoricalMeaningsAndRejectTheUnusedValidatedState()
    {
        Assert.NotNull(typeof(SecurityMatrixStatuses).GetField(nameof(SecurityMatrixStatuses.Obsolete)));
        Assert.Null(typeof(SecurityMatrixStatuses).GetField("Archived"));
        Assert.NotNull(typeof(SecurityMatrixVersionStatuses).GetField(nameof(SecurityMatrixVersionStatuses.Archived)));
        Assert.Null(typeof(SecurityMatrixVersionStatuses).GetField("Obsolete"));
        Assert.Null(typeof(SecurityMatrixStatuses).GetField("Validated"));
        Assert.Null(typeof(SecurityMatrixVersionStatuses).GetField("Validated"));

        using var db = CreateDbContext();
        var model = db.GetService<IDesignTimeModel>().Model;
        var matrixConstraint = Assert.Single(model.FindEntityType(typeof(SecurityMatrix))!.GetCheckConstraints(),
            constraint => constraint.Name == "CK_SecurityMatrix_Status");
        var versionConstraint = Assert.Single(model.FindEntityType(typeof(SecurityMatrixVersion))!.GetCheckConstraints(),
            constraint => constraint.Name == "CK_SecurityMatrixVersion_Status");
        Assert.Contains("Obsolete", matrixConstraint.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("Archived", matrixConstraint.Sql, StringComparison.Ordinal);
        Assert.Contains("Archived", versionConstraint.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("Obsolete", versionConstraint.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("Validated", matrixConstraint.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("Validated", versionConstraint.Sql, StringComparison.Ordinal);
    }

    private sealed class TestQueueRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;

        public Task UpdateProgressAsync(
            int? percent,
            long? current,
            long? total,
            string message,
            CancellationToken cancellationToken,
            string? checkpointToken = null)
        {
            return Task.CompletedTask;
        }

        public Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void MatrixAndReconciliationUseTheExpectedNoActionForeignKeysAndIndexes()
    {
        using var db = CreateDbContext();
        var model = db.GetService<IDesignTimeModel>().Model;
        var matrix = model.FindEntityType(typeof(SecurityMatrix))!;
        var version = model.FindEntityType(typeof(SecurityMatrixVersion))!;
        var row = model.FindEntityType(typeof(SecurityMatrixRow))!;
        var reconciliation = model.FindEntityType(typeof(AccessReconciliationRun))!;
        var reconciliationResult = model.FindEntityType(typeof(AccessReconciliationResult))!;

        Assert.Equal(ValueGenerated.OnAdd, matrix.FindProperty(nameof(SecurityMatrix.Id))!.ValueGenerated);
        AssertSimpleForeignKey<MatrixGroup>(matrix, nameof(SecurityMatrix.MatrixGroupId), true, "FK_SecurityMatrix_MatrixGroup_MatrixGroupId");
        AssertSimpleForeignKey<TechnicalPlatform>(matrix, nameof(SecurityMatrix.TechnicalPlatformId), false, "FK_SecurityMatrix_TechnicalPlatform_TechnicalPlatformId");
        AssertSimpleForeignKey<BusinessApplication>(matrix, nameof(SecurityMatrix.BusinessApplicationId), false, "FK_SecurityMatrix_BusinessApplication_BusinessApplicationId");
        AssertSimpleForeignKey<OrganizationUnit>(matrix, nameof(SecurityMatrix.OrganizationUnitId), false, "FK_SecurityMatrix_OrganizationUnit_OrganizationUnitId");
        AssertSimpleForeignKey<Person>(matrix, nameof(SecurityMatrix.OwnerPersonId), false, "FK_SecurityMatrix_OwnerPerson");
        AssertCompositeForeignKey<SecurityMatrixVersion>(
            matrix,
            new[] { nameof(SecurityMatrix.CurrentVersionId), nameof(SecurityMatrix.Id) },
            new[] { nameof(SecurityMatrixVersion.Id), nameof(SecurityMatrixVersion.SecurityMatrixId) },
            "FK_SecurityMatrix_SecurityMatrixVersion_CurrentVersionId_Id");
        AssertCompositeForeignKey<SecurityMatrixVersion>(
            matrix,
            new[] { nameof(SecurityMatrix.PublishedVersionId), nameof(SecurityMatrix.Id) },
            new[] { nameof(SecurityMatrixVersion.Id), nameof(SecurityMatrixVersion.SecurityMatrixId) },
            "FK_SecurityMatrix_SecurityMatrixVersion_PublishedVersionId_Id");

        Assert.Contains(version.GetKeys(), key =>
            key.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(SecurityMatrixVersion.Id), nameof(SecurityMatrixVersion.SecurityMatrixId) }));

        AssertSimpleForeignKey<SecurityMatrix>(reconciliation, nameof(AccessReconciliationRun.SecurityMatrixId), false, "FK_AccessReconciliationRun_SecurityMatrix_SecurityMatrixId");
        AssertCompositeForeignKey<SecurityMatrixVersion>(
            reconciliation,
            new[] { nameof(AccessReconciliationRun.SecurityMatrixVersionId), nameof(AccessReconciliationRun.SecurityMatrixId) },
            new[] { nameof(SecurityMatrixVersion.Id), nameof(SecurityMatrixVersion.SecurityMatrixId) },
            "FK_AccessReconciliationRun_SecurityMatrixVersion_SecurityMatrixVersionId_SecurityMatrixId");

        AssertSimpleForeignKey<SecurityMatrixVersion>(row, nameof(SecurityMatrixRow.SecurityMatrixVersionId), true, "FK_SecurityMatrixRow_SecurityMatrixVersion_SecurityMatrixVersionId");
        AssertSimpleForeignKey<Person>(row, nameof(SecurityMatrixRow.PersonId), false, "FK_SecurityMatrixRow_Person_PersonId");
        AssertSimpleForeignKey<Account>(row, nameof(SecurityMatrixRow.AccountId), false, "FK_SecurityMatrixRow_Account_AccountId");
        AssertSimpleForeignKey<TechnicalPlatform>(row, nameof(SecurityMatrixRow.TechnicalPlatformId), false, "FK_SecurityMatrixRow_TechnicalPlatform_TechnicalPlatformId");
        AssertSimpleForeignKey<BusinessApplication>(row, nameof(SecurityMatrixRow.BusinessApplicationId), false, "FK_SecurityMatrixRow_BusinessApplication_BusinessApplicationId");
        AssertSimpleForeignKey<OrganizationUnit>(row, nameof(SecurityMatrixRow.OrganizationUnitId), false, "FK_SecurityMatrixRow_OrganizationUnit_OrganizationUnitId");
        AssertSimpleForeignKey<Position>(row, nameof(SecurityMatrixRow.PositionId), false, "FK_SecurityMatrixRow_Position_PositionId");
        AssertSimpleForeignKey<TechnicalAccessResource>(row, nameof(SecurityMatrixRow.TechnicalAccessResourceId), false, "FK_SecurityMatrixRow_TechnicalAccessResource_TechnicalAccessResourceId");
        AssertSimpleForeignKey<TechnicalRole>(row, nameof(SecurityMatrixRow.TechnicalRoleId), false, "FK_SecurityMatrixRow_TechnicalRole_TechnicalRoleId");
        AssertSimpleForeignKey<TechnicalPermission>(row, nameof(SecurityMatrixRow.TechnicalPermissionId), false, "FK_SecurityMatrixRow_TechnicalPermission_TechnicalPermissionId");
        AssertSimpleForeignKey<SecurityMatrixRow>(reconciliationResult, nameof(AccessReconciliationResult.SecurityMatrixRowId), false, "FK_AccessReconciliationResult_SecurityMatrixRow");

        foreach (var removedProperty in new[] { "IsRequired", "IsAllowed", "IsForbidden", "RequiresCertification" })
        {
            Assert.Null(row.FindProperty(removedProperty));
            Assert.Null(typeof(SecurityMatrixRowResponse).GetProperty(removedProperty));
        }
        var targetConstraint = Assert.Single(row.GetCheckConstraints(), constraint =>
            constraint.Name == "CK_SecurityMatrixRow_SingleTechnicalTarget");
        Assert.Equal("[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL", targetConstraint.Sql);

        AssertIndex(matrix, false, nameof(SecurityMatrix.MatrixGroupId));
        AssertIndex(matrix, false, nameof(SecurityMatrix.TechnicalPlatformId));
        AssertIndex(matrix, false, nameof(SecurityMatrix.BusinessApplicationId));
        AssertIndex(matrix, false, nameof(SecurityMatrix.OrganizationUnitId));
        AssertIndex(matrix, false, nameof(SecurityMatrix.OwnerPersonId));
        AssertIndex(matrix, false, nameof(SecurityMatrix.CurrentVersionId), nameof(SecurityMatrix.Id));
        AssertIndex(matrix, false, nameof(SecurityMatrix.PublishedVersionId), nameof(SecurityMatrix.Id));
        AssertIndex(reconciliation, false, nameof(AccessReconciliationRun.SecurityMatrixId));
        AssertIndex(reconciliation, false, nameof(AccessReconciliationRun.SecurityMatrixVersionId), nameof(AccessReconciliationRun.SecurityMatrixId));
        AssertIndex(row, true, nameof(SecurityMatrixRow.SecurityMatrixVersionId), nameof(SecurityMatrixRow.RowNumber));
        AssertIndex(row, false, nameof(SecurityMatrixRow.PersonId));
        AssertIndex(row, false, nameof(SecurityMatrixRow.AccountId));
        AssertIndex(row, false, nameof(SecurityMatrixRow.TechnicalPlatformId));
        AssertIndex(row, false, nameof(SecurityMatrixRow.BusinessApplicationId));
        AssertIndex(row, false, nameof(SecurityMatrixRow.OrganizationUnitId));
        AssertIndex(row, false, nameof(SecurityMatrixRow.PositionId));
        AssertIndex(row, false, nameof(SecurityMatrixRow.TechnicalAccessResourceId));
        AssertIndex(row, false, nameof(SecurityMatrixRow.TechnicalRoleId));
        AssertIndex(row, false, nameof(SecurityMatrixRow.TechnicalPermissionId));
        AssertIndex(reconciliationResult, false, nameof(AccessReconciliationResult.SecurityMatrixRowId));

        var codeIndex = Assert.Single(matrix.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(SecurityMatrix.Code) }));
        Assert.True(codeIndex.IsUnique);
        Assert.Equal("[IsDeleted] = 0", codeIndex.GetFilter());
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void MatrixPoliciesPublicContractWorkerAndHiddenFrontendPreserveGovernedLifecycles()
    {
        var policy = ModelActionExecutionPolicies.Find(
            ModelActionExecutionPolicies.SecurityMatrixEntityType,
            ExecutionOperationTypes.Delete);
        Assert.NotNull(policy);
        Assert.Equal(ActionExecutionModes.Governed, policy!.Mode);
        Assert.Equal(0, policy.RequiredApprovalCount);
        Assert.Equal(ActionExecutionModes.All, policy.AllowedModes);

        Assert.Null(typeof(SaveSecurityMatrixRequest).GetProperty("Status"));
        Assert.Null(typeof(SaveSecurityMatrixRequest).GetProperty("CurrentVersionId"));
        Assert.Null(typeof(SaveSecurityMatrixRequest).GetProperty("PublishedVersionId"));
        Assert.Null(typeof(SaveSecurityMatrixRequest).GetProperty("IsBaseline"));
        Assert.Equal(typeof(Guid), typeof(SaveSecurityMatrixRequest).GetProperty("MatrixGroupId")!.PropertyType);
        Assert.Null(typeof(SaveSecurityMatrixRequest).GetProperty("MatrixGroup"));

        var root = FindRepositoryRoot();
        var controller = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Api", "Controllers", "SecurityMatricesController.cs"));
        var contractsDirectory = Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Application",
            "Matrices"
        );
        var contractFiles = new[]
        {
            "MatrixTemplateResponse.cs",
            "SaveMatrixTemplateRequest.cs",
            "MatrixTemplateFieldResponse.cs",
            "SaveMatrixTemplateFieldRequest.cs",
            "SecurityMatrixResponse.cs",
            "SaveSecurityMatrixRequest.cs",
            "SecurityMatrixVersionResponse.cs",
            "SecurityMatrixRowResponse.cs",
            "SecurityMatrixApprovalResponse.cs",
            "IMatrixPublicBoundaryService.cs",
        };
        var contracts = string.Concat(
            contractFiles.Select(fileName =>
                File.ReadAllText(
                    Path.Combine(
                        contractsDirectory,
                        fileName
                    )
                )
            )
        );
        var boundary = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "MatrixPublicBoundaryService.cs"));
        var worker = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs"));
        var frontend = File.ReadAllText(Path.Combine(root, "frontend", "src", "pages", "MatrixPage.tsx"));
        var app = File.ReadAllText(Path.Combine(root, "frontend", "src", "app", "App.tsx"));
        var navigation = File.ReadAllText(Path.Combine(root, "frontend", "src", "config", "navigationMenu.ts"));
        var actionPolicyForm = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "access-approval-policy", "components", "ApprovalPolicyForm.tsx"));
        var actionPolicyPresentation = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "access-approval-policy", "domain", "actionGovernancePresentation.ts"));
        var entityPresentation = File.ReadAllText(Path.Combine(root, "frontend", "src", "shared", "domain", "modelEntityTypePresentation.ts"));
        Assert.Contains("DeleteMatrixAsync", controller, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteMatrixByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("ApplyPublishVersionByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("Eliminación pendiente", frontend, StringComparison.Ordinal);
        Assert.DoesNotContain("SaveSecurityMatrixRowRequest", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("ResolveRowWriteAsync", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("ResolveRowWriteAsync", boundary, StringComparison.Ordinal);
        Assert.Contains("ToRowResponsesAsync", boundary, StringComparison.Ordinal);
        Assert.DoesNotContain("<span>Estado</span>", frontend, StringComparison.Ordinal);
        Assert.Contains("'status', 'currentVersionId', 'publishedVersionId', 'isBaseline'", frontend, StringComparison.Ordinal);
        Assert.DoesNotContain("mostrar elimin", frontend, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MatrixPage", app, StringComparison.Ordinal);
        Assert.Contains("<Route path=\"matrices\" element={<Navigate to=\"/\" replace />} />", app, StringComparison.Ordinal);
        Assert.Contains("<Route path=\"matrix-import\" element={<Navigate to=\"/\" replace />} />", app, StringComparison.Ordinal);
        Assert.DoesNotContain("to: '/matrices'", navigation, StringComparison.Ordinal);
        Assert.DoesNotContain("to: '/matrix-import'", navigation, StringComparison.Ordinal);
        Assert.Contains(
            "HIDDEN_ACTION_POLICY_ENTITY_TYPES = new Set([\"MatrixGroup\", \"MatrixTemplate\", \"SecurityMatrix\", \"MatrixImport\", \"SoDRule\", \"SoDViolation\"])",
            actionPolicyPresentation,
            StringComparison.Ordinal);
        Assert.Contains("SecurityMatrix: 'Matriz de Seguridad'", entityPresentation, StringComparison.Ordinal);
        Assert.Contains("PublishVersion: \"Publicar versión\"", actionPolicyPresentation, StringComparison.Ordinal);
        Assert.Contains("actionGovernanceOperationLabel", actionPolicyForm, StringComparison.Ordinal);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedDeleteKeepsMatrixEffectiveUntilExecutionAndPreservesHistoryAndRelations()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var group = new MatrixGroup { Code = "GRUPO", Name = "Grupo de prueba" };
        var approver = new SysUser { Username = "aprobador-historico", DisplayName = "Aprobador histórico", IsActive = true };
        db.AddRange(group, approver); await db.SaveChangesAsync();
        var matrix = new SecurityMatrix { MatrixGroupId = group.Id, Code = "MATRIX_GOVERNED", Name = "Matriz de prueba",
            MatrixType = "ByUser", Status = SecurityMatrixStatuses.Obsolete };
        db.SecurityMatrices.Add(matrix);
        await db.SaveChangesAsync();

        var version = new SecurityMatrixVersion
        {
            SecurityMatrixId = matrix.Id,
            VersionNumber = 1,
            Status = SecurityMatrixVersionStatuses.Published,
            ChangeSummary = "Versión histórica",
            RowCount = 1,
            Hash = "HASH"
        };
        db.SecurityMatrixVersions.Add(version);
        await db.SaveChangesAsync();
        matrix.CurrentVersionId = version.Id;
        matrix.PublishedVersionId = version.Id;
        db.SecurityMatrixRows.Add(new SecurityMatrixRow
        {
            SecurityMatrixVersionId = version.Id,
            RowNumber = 1,
            SourceFile = "matrix.csv",
            SourceSheet = "Accesos",
            MatrixPattern = "ByUser"
        });
        db.SecurityMatrixApprovals.Add(new SecurityMatrixApproval
        {
            SecurityMatrixId = matrix.Id,
            SecurityMatrixVersionId = version.Id,
            ApproverSysUserId = approver.Id,
            Decision = "Approved"
        });
        db.MatrixImportBatches.Add(new MatrixImportBatch
        {
            ImportNumber = "IMP-MATRIX-001",
            MatrixId = matrix.Id,
            MatrixGroupId = matrix.MatrixGroupId,
            FileName = "matrix.csv",
            Status = MatrixImportStatuses.Committed,
            CreatedVersionId = version.Id,
            CommittedAt = DateTimeOffset.UtcNow
        });
        db.AccessReconciliationRuns.Add(new AccessReconciliationRun
        {
            RunNumber = "REC-MATRIX-001",
            SecurityMatrixId = matrix.Id,
            SecurityMatrixVersionId = version.Id,
            Status = "Completed",
            FinishedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var service = CreateMatrixService(db);
        var requested = await service.DeleteMatrixAsync(matrix.PublicId);
        Assert.True(
            requested.Status == UseCaseHttpStatus.Created,
            $"Se esperaba la tarea gobernada, pero se recibió {requested.Status}: {JsonSerializer.Serialize(requested.Value)}");
        Assert.False((await db.SecurityMatrices.IgnoreQueryFilters().SingleAsync(x => x.Id == matrix.Id)).IsDeleted);
        Assert.False((await db.SecurityMatrixVersions.IgnoreQueryFilters().SingleAsync(x => x.Id == version.Id)).IsDeleted);
        Assert.False((await db.SecurityMatrixRows.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.False((await db.SecurityMatrixApprovals.IgnoreQueryFilters().SingleAsync()).IsDeleted);

        await service.DecorateMatrixDeletionStateAsync(new[] { matrix });
        Assert.True(matrix.DeletionPending);
        Assert.NotNull(matrix.DeletionTaskId);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ValidateMatrixMutationAsync(matrix.PublicId))!.Status);

        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.SecurityMatrixEntityType);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteMatrixByInternalIdAsync(matrix.Id, task.Id));
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var applied = await service.ApplyDeleteMatrixByInternalIdAsync(matrix.Id, task.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteMatrixByInternalIdAsync(matrix.Id, task.Id)).Status);
        db.ChangeTracker.Clear();

        var deleted = await db.SecurityMatrices.IgnoreQueryFilters().SingleAsync(x => x.Id == matrix.Id);
        Assert.True(deleted.IsDeleted);
        Assert.Equal(SecurityMatrixStatuses.Obsolete, deleted.Status);
        Assert.Equal(version.Id, deleted.CurrentVersionId);
        Assert.Equal(version.Id, deleted.PublishedVersionId);
        Assert.False(deleted.IsBaseline);
        Assert.False((await db.SecurityMatrixVersions.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.False((await db.SecurityMatrixRows.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.False((await db.SecurityMatrixApprovals.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.False((await db.MatrixImportBatches.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.False((await db.AccessReconciliationRuns.IgnoreQueryFilters().SingleAsync()).IsDeleted);
    }

    [Fact]
    public async Task BaselinePendingApprovalOpenImportAndRunningReconciliationBlockDelete()
    {
        await using var db = CreateDbContext();
        var matrix = CreateMatrix("MATRIX_BLOCKED");
        matrix.IsBaseline = true;
        db.SecurityMatrices.Add(matrix);
        await db.SaveChangesAsync();
        var service = CreateMatrixService(db);

        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteMatrixAsync(matrix.PublicId)).Status);
        matrix.IsBaseline = false;
        matrix.Status = SecurityMatrixStatuses.PendingApproval;
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteMatrixAsync(matrix.PublicId)).Status);

        matrix.Status = SecurityMatrixStatuses.Draft;
        var batch = new MatrixImportBatch
        {
            ImportNumber = "IMP-MATRIX-BLOCKED",
            MatrixId = matrix.Id,
            MatrixGroupId = matrix.MatrixGroupId,
            FileName = "matrix.csv",
            Status = MatrixImportStatuses.Uploaded
        };
        db.MatrixImportBatches.Add(batch);
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteMatrixAsync(matrix.PublicId)).Status);

        batch.Status = MatrixImportStatuses.Committed;
        db.AccessReconciliationRuns.Add(new AccessReconciliationRun
        {
            RunNumber = "REC-MATRIX-BLOCKED",
            SecurityMatrixId = matrix.Id,
            Status = "Running"
        });
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteMatrixAsync(matrix.PublicId)).Status);
        Assert.Empty(await db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => x.EntityType == ModelActionExecutionPolicies.SecurityMatrixEntityType)
            .ToListAsync());
    }

    [Fact]
    public async Task ReconciliationInfersMatrixFromVersionAndRejectsAMismatchedPair()
    {
        await using var db = CreateDbContext();
        var first = CreateMatrix("MATRIX_RECON_1");
        var second = CreateMatrix("MATRIX_RECON_2");
        db.SecurityMatrices.Add(first);
        await db.SaveChangesAsync();
        db.SecurityMatrices.Add(second);
        await db.SaveChangesAsync();
        var version = new SecurityMatrixVersion
        {
            SecurityMatrixId = first.Id,
            VersionNumber = 1,
            Status = SecurityMatrixVersionStatuses.Approved,
            Hash = "HASH-RECON"
        };
        db.SecurityMatrixVersions.Add(version);
        await db.SaveChangesAsync();

        var service = new AccessReconciliationService(db, new NoOpAuditWriter());
        var completed = await service.RunAsync(new RunAccessReconciliationRequest(SecurityMatrixVersionId: version.PublicId));
        var run = await db.AccessReconciliationRuns.SingleAsync(x => x.PublicId == completed.RunId);
        Assert.Equal(first.Id, run.SecurityMatrixId);
        Assert.Equal(version.Id, run.SecurityMatrixVersionId);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunAsync(
            new RunAccessReconciliationRequest(second.PublicId, version.PublicId)));
        Assert.Equal("La versión indicada no pertenece a la Matriz de Seguridad solicitada.", error.Message);

        first.IsDeleted = true;
        await db.SaveChangesAsync();
        var deletedMatrixError = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunAsync(
            new RunAccessReconciliationRequest(SecurityMatrixVersionId: version.PublicId)));
        Assert.Equal(
            "La versión de Matriz de Seguridad no existe, fue eliminada o pertenece a una Matriz eliminada.",
            deletedMatrixError.Message);
    }

    [Fact]
    public async Task OnlyRowsFromOperationalVersionsAndMatricesBlockCatalogDeletes()
    {
        await using var db = CreateDbContext();
        var matrix = CreateMatrix("MATRIX_ROW_OPERATIONAL");
        db.SecurityMatrices.Add(matrix);
        await db.SaveChangesAsync();
        var version = new SecurityMatrixVersion
        {
            SecurityMatrixId = matrix.Id,
            VersionNumber = 1,
            Status = SecurityMatrixVersionStatuses.Draft,
            Hash = "HASH-ROW-OPERATIONAL"
        };
        db.SecurityMatrixVersions.Add(version);
        await db.SaveChangesAsync();
        db.SecurityMatrixRows.Add(new SecurityMatrixRow
        {
            SecurityMatrixVersionId = version.Id,
            RowNumber = 1,
            SourceFile = "matrix.csv",
            SourceSheet = "Accesos",
            MatrixPattern = "ByUser"
        });
        await db.SaveChangesAsync();

        Assert.Equal(1, await SecurityMatrixRowLifecycleQuery.Operational(db).CountAsync());

        foreach (var historicalStatus in new[] { SecurityMatrixVersionStatuses.Rejected, SecurityMatrixVersionStatuses.Archived })
        {
            version.Status = historicalStatus;
            await db.SaveChangesAsync();
            Assert.Empty(await SecurityMatrixRowLifecycleQuery.Operational(db).ToListAsync());
        }

        version.Status = SecurityMatrixVersionStatuses.Published;
        matrix.IsDeleted = true;
        await db.SaveChangesAsync();
        Assert.Empty(await SecurityMatrixRowLifecycleQuery.Operational(db).ToListAsync());
    }

    [Fact]
    public void InitialMigrationDesignerAndSnapshotContainTheRelationalContract()
    {
        var root = FindRepositoryRoot();
        var artifacts = new[]
        {
            File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs")),
            File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.Designer.cs")),
            File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "SataxisDbContextModelSnapshot.cs"))
        };
        foreach (var artifact in artifacts)
        {
            foreach (var name in new[]
                     {
                         "FK_SecurityMatrix_TechnicalPlatform_TechnicalPlatformId",
                         "FK_SecurityMatrix_BusinessApplication_BusinessApplicationId",
                         "FK_SecurityMatrix_SecurityMatrixVersion_CurrentVersionId_Id",
                         "FK_SecurityMatrix_SecurityMatrixVersion_PublishedVersionId_Id",
                         "FK_AccessReconciliationRun_SecurityMatrix_SecurityMatrixId",
                         "FK_AccessReconciliationRun_SecurityMatrixVersion_SecurityMatrixVersionId_SecurityMatrixId",
                         "FK_SecurityMatrixRow_SecurityMatrixVersion_SecurityMatrixVersionId",
                         "FK_SecurityMatrixRow_Person_PersonId",
                         "FK_SecurityMatrixRow_Account_AccountId",
                         "FK_SecurityMatrixRow_TechnicalPlatform_TechnicalPlatformId",
                         "FK_SecurityMatrixRow_BusinessApplication_BusinessApplicationId",
                         "FK_SecurityMatrixRow_TechnicalRole_TechnicalRoleId",
                         "FK_SecurityMatrixRow_TechnicalPermission_TechnicalPermissionId",
                         "FK_AccessReconciliationResult_SecurityMatrixRow",
                         "AK_SecurityMatrixVersion_Id_SecurityMatrixId",
                         "CK_AccessReconciliationRun_MatrixRequiredForVersion",
                         "CK_SecurityMatrixRow_SingleTechnicalTarget"
                     })
            {
                Assert.Contains(name, artifact, StringComparison.Ordinal);
            }
        }
        Assert.Contains("filter: \"[IsDeleted] = 0\"", artifacts[0], StringComparison.Ordinal);

        var rowTableStart = artifacts[0].IndexOf("name: \"SecurityMatrixRow\"", StringComparison.Ordinal);
        var rowTableEnd = artifacts[0].IndexOf("migrationBuilder.CreateTable(", rowTableStart + 1, StringComparison.Ordinal);
        var rowTable = artifacts[0][rowTableStart..rowTableEnd];
        Assert.Contains("[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL", rowTable, StringComparison.Ordinal);
        foreach (var removedColumn in new[] { "IsRequired", "IsAllowed", "IsForbidden", "RequiresCertification" })
            Assert.DoesNotContain($"{removedColumn} = table.Column", rowTable, StringComparison.Ordinal);

        foreach (var modelArtifact in artifacts.Skip(1))
        {
            var rowEntityStart = modelArtifact.IndexOf(
                "modelBuilder.Entity(\"SATAxis.Domain.Entities.SecurityMatrixRow\"",
                StringComparison.Ordinal);
            var rowEntityEnd = modelArtifact.IndexOf("modelBuilder.Entity(", rowEntityStart + 1, StringComparison.Ordinal);
            var rowEntity = modelArtifact[rowEntityStart..rowEntityEnd];
            Assert.Contains("[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL", rowEntity, StringComparison.Ordinal);
            foreach (var removedProperty in new[] { "IsRequired", "IsAllowed", "IsForbidden", "RequiresCertification" })
                Assert.DoesNotContain($"b.Property<bool>(\"{removedProperty}\")", rowEntity, StringComparison.Ordinal);
        }
    }

    private static SecurityMatrixService CreateMatrixService(SataxisDbContext db)
    {
        var current = new TestCurrentSysUserService();
        return new SecurityMatrixService(
            db,
            current,
            new NoOpAuditWriter(),
            new MatrixPublicBoundaryService(db),
            new AccessChangeTaskApplicationService(db, current));
    }

    private static SecurityMatrix CreateMatrix(string code)
    {
        return new()
        {
            Id = Interlocked.Increment(ref _nextMatrixId),
            MatrixGroupId = 1,
            Code = code,
            Name = code,
            MatrixType = "ByUser",
            Status = SecurityMatrixStatuses.Draft
        };
    }

    private static void AssertSimpleForeignKey<TPrincipal>(
        IEntityType dependent,
        string propertyName,
        bool isRequired,
        string constraintName
    )
    {
        var foreignKey = Assert.Single(dependent.GetForeignKeys(), key =>
            key.PrincipalEntityType.ClrType == typeof(TPrincipal)
            && key.Properties.Select(property => property.Name).SequenceEqual(new[] { propertyName }));
        Assert.Equal(isRequired, foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(constraintName, foreignKey.GetConstraintName());
    }

    private static void AssertCompositeForeignKey<TPrincipal>(
        IEntityType dependent,
        string[] properties,
        string[] principalProperties,
        string constraintName
    )
    {
        var foreignKey = Assert.Single(dependent.GetForeignKeys(), key =>
            key.PrincipalEntityType.ClrType == typeof(TPrincipal)
            && key.Properties.Select(property => property.Name).SequenceEqual(properties));
        Assert.False(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(principalProperties, foreignKey.PrincipalKey.Properties.Select(property => property.Name));
        Assert.Equal(constraintName, foreignKey.GetConstraintName());
    }

    private static void AssertIndex(
        IEntityType entity,
        bool isUnique,
        params string[] properties
    )
    {
        var index = Assert.Single(entity.GetIndexes(), candidate =>
            candidate.Properties.Select(property => property.Name).SequenceEqual(properties));
        Assert.Equal(isUnique, index.IsUnique);
        Assert.True(string.IsNullOrWhiteSpace(index.GetFilter()));
    }

    private static SataxisDbContext CreateDbContext(ICurrentSysUserService? currentSysUser = null)
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"security-matrix-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options, currentSysUser ?? new TestCurrentSysUserService());
        db.MatrixGroups.Add(new MatrixGroup
        {
            Id = 1,
            Code = "PRUEBAS",
            Name = "Pruebas",
            Description = "Grupo de prueba"
        });
        db.SaveChanges();
        return db;
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend"))) return current.FullName;
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio.");
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public TestCurrentSysUserService(
            string username = "prueba-security-matrix",
            Guid? publicId = null
        )
        {
            Username = username;
            SysUserPublicId = publicId ?? Guid.NewGuid();
        }

        public Guid? SysUserPublicId { get; }
        public long? SysUserId { get; set; }
        public string Username { get; }
        public IReadOnlyList<string> Roles => new[] { "SUPER_ADMIN" };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "security-matrix-lifecycle-test";
        public string RequestPath => "/tests/security-matrix-lifecycle";
        public string HttpMethod => "DELETE";
    }

    private sealed class NoOpAuditWriter : IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            return Task.CompletedTask;
        }
    }
}
