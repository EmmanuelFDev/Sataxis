using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ANewDraftAndItsHeaderPreserveThePublishedBaselineUntilAtomicPublication()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedPublishedAsync(db);
        db.Add(new SecurityMatrix { MatrixGroupId = seed.Matrix.MatrixGroupId, Code = "BORRADOR-VACIO", Name = "Otro borrador",
            MatrixType = seed.Matrix.MatrixType, Status = SecurityMatrixStatuses.Draft }); await db.SaveChangesAsync();
        var service = Service(db, seed.Requester); var boundary = new MatrixPublicBoundaryService(db);
        var draft = await service.CreateVersionAsync(seed.Matrix.PublicId, "Nueva revisión");
        var header = await boundary.ToMatrixResponseAsync(seed.Matrix);
        Assert.True(header.EditingDraft); Assert.True(header.IsBaseline); Assert.Equal(seed.Version.PublicId, header.PublishedVersionId);
        var request = WithName(header, "Nombre del borrador");
        var saved = await service.UpdateDefinitionAsync(seed.Matrix.PublicId, request);
        Assert.Equal(OperationStatus.Success, saved.Status); Assert.Null(saved.Value!.GovernedTask); Assert.True(saved.Value.EditingDraft);
        Assert.Equal("Nombre del borrador", saved.Value.Name); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        await using (var unchanged = fixture.CreateContext())
        {
            var effective = await unchanged.SecurityMatrices.SingleAsync(x => x.Id == seed.Matrix.Id);
            Assert.Equal("Vigente", effective.Name); Assert.True(effective.IsBaseline); Assert.Equal(seed.Version.Id, effective.PublishedVersionId);
            Assert.Equal(SecurityMatrixVersionStatuses.Published, (await unchanged.SecurityMatrixVersions.SingleAsync(x => x.Id == seed.Version.Id)).Status);
            Assert.Equal(1, await unchanged.SecurityMatrixRows.CountAsync(x => x.SecurityMatrixVersionId == seed.Version.Id));
        }
        var submit = await service.SubmitForApprovalAsync(seed.Matrix.PublicId, operationReason: "Publicar matriz"); Assert.Equal(UseCaseHttpStatus.Created, submit.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
        var before = JsonSerializer.Deserialize<SecurityMatrixPublicationSnapshot>(snapshot.BeforeJson)!;
        var after = JsonSerializer.Deserialize<SecurityMatrixPublicationSnapshot>(snapshot.AfterJson)!;
        Assert.Equal("Vigente", before.Definition!.Name); Assert.Equal("Nombre del borrador", after.Definition!.Name);
        Assert.Equal(draft.Id, after.VersionId); Assert.NotNull(snapshot.ApplicationCheckpointJson);
        Assert.NotNull(await service.ValidateMatrixMutationAsync(seed.Matrix.PublicId));
        Assert.Equal(OperationStatus.Conflict, (await service.UpdateDefinitionAsync(seed.Matrix.PublicId,
            WithName(await boundary.ToMatrixResponseAsync(seed.Matrix), "No pisar propuesta"))).Status);
        await ApproveAsync(db, seed.Approver, task);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        await using var verify = fixture.CreateContext(); var published = await verify.SecurityMatrices.SingleAsync(x => x.Id == seed.Matrix.Id);
        Assert.Equal("Nombre del borrador", published.Name); Assert.True(published.IsBaseline);
        Assert.Equal(draft.Id, (await verify.SecurityMatrixVersions.SingleAsync(x => x.Id == published.PublishedVersionId)).PublicId);
        Assert.Equal(SecurityMatrixVersionStatuses.Archived, (await verify.SecurityMatrixVersions.SingleAsync(x => x.Id == seed.Version.Id)).Status);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(1, await verify.SecurityMatrixRows.CountAsync());
        var untouched = await verify.SecurityMatrices.SingleAsync(x => x.Code == "BORRADOR-VACIO");
        Assert.Equal(SecurityMatrixStatuses.Draft, untouched.Status); Assert.Null(untouched.PublishedVersionId); Assert.False(untouched.IsBaseline);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EffectiveHeaderChangesUseTheirPolicyAndCannotApplyAlteredEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedPublishedAsync(db);
        var service = Service(db, seed.Requester); var boundary = new MatrixPublicBoundaryService(db);
        var original = await boundary.ToMatrixResponseAsync(seed.Matrix);
        Assert.Null((await service.UpdateDefinitionAsync(original.Id, PutSecurityMatrixRequest.From(original))).Value!.GovernedTask);
        var result = await service.UpdateDefinitionAsync(original.Id, WithName(original, "Efectivo aprobado"));
        Assert.True(result.Status == OperationStatus.Success, result.Error); Assert.Equal("Vigente", result.Value!.Name);
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Equal(ExecutionOperationTypes.UpdateAttributes, task.OperationType);
        Assert.NotNull(result.Value.GovernedTask);
        await ApproveAsync(db, seed.Approver, task);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); var approvedJson = snapshot.AfterJson;
        var altered = JsonNode.Parse(approvedJson)!.AsObject(); altered["name"] = "Alterado"; snapshot.AfterJson = altered.ToJsonString(); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDefinitionByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear(); snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); snapshot.AfterJson = approvedJson; await db.SaveChangesAsync();
        await service.ApplyDefinitionByInternalTaskIdAsync(task.Id);
        await using var verify = fixture.CreateContext(); var effective = await verify.SecurityMatrices.SingleAsync();
        Assert.Equal("Efectivo aprobado", effective.Name); Assert.Equal(seed.Version.Id, effective.PublishedVersionId); Assert.True(effective.IsBaseline);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt); Assert.Single(await verify.SecurityMatrixVersions.ToArrayAsync());
    }

    private static PutSecurityMatrixRequest WithName(SecurityMatrixResponse value, string name) => new()
    {
        RowVersion = value.RowVersion, Code = value.Code, Name = name, Description = value.Description, MatrixType = value.MatrixType,
        TechnicalPlatformId = value.TechnicalPlatformId, BusinessApplicationId = value.BusinessApplicationId, OrganizationUnitId = value.OrganizationUnitId,
        OwnerPersonId = value.OwnerPersonId, EffectiveFrom = value.EffectiveFrom, EffectiveTo = value.EffectiveTo, Notes = value.Notes,
        OperationReason = "Actualizar cabecera de la matriz de prueba."
    };

    private static async Task ApproveAsync(SataxisDbContext db, SysUser approver, ExecutionQueueItem task)
    {
        var workflow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver))
            .ApproveAsync(task.PublicId, new("Revisado", workflow.PublicId))).Status);
    }

    private static async Task<PublishedSeed> SeedPublishedAsync(SataxisDbContext db)
    {
        var requester = new SysUser { Username = "solicitante", DisplayName = "Solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprobador", DisplayName = "Aprobador", Email = "aprobador@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var group = new MatrixGroup { Code = "GRUPO", Name = "Grupo" }; db.AddRange(requester, approver, role, group); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        foreach (var operation in new[] { ExecutionOperationTypes.PublishVersion, ExecutionOperationTypes.UpdateAttributes })
            db.Add(new ActionGovernancePolicy { Code = operation, Name = "Gobierno " + operation, EntityType = nameof(SecurityMatrix), OperationType = operation,
                ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        var matrix = new SecurityMatrix { MatrixGroupId = group.Id, Code = "MATRIZ", Name = "Vigente", Description = "Conservar", MatrixType = "ByUser",
            Status = SecurityMatrixStatuses.Published, IsBaseline = true, EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-2) }; db.Add(matrix); await db.SaveChangesAsync();
        var version = new SecurityMatrixVersion { SecurityMatrixId = matrix.Id, VersionNumber = 1, Status = SecurityMatrixVersionStatuses.Published, RowCount = 1 };
        db.Add(version); await db.SaveChangesAsync(); matrix.CurrentVersionId = version.Id; matrix.PublishedVersionId = version.Id;
        db.Add(new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 1, ExpectedAccessType = "Allowed", MatrixPattern = "ByUser", DynamicValuesJson = "{}", Status = "Active" });
        await db.SaveChangesAsync(); return new(matrix, version, requester, approver);
    }
    private sealed record PublishedSeed(SecurityMatrix Matrix, SecurityMatrixVersion Version, SysUser Requester, SysUser Approver);
}
